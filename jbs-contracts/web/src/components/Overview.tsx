// Reports, Overview (D-147): the whole picture for the Group Head and executives. Headline numbers, renewal risk with the value at
// stake, a table by owner, the pipeline, suppliers, data quality and control. Every count is only of contracts the viewer may see.
// Charts are plain bars in one hue with their numbers in words beside them, so nothing is told by colour alone.
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, ArrowRight, CalendarClock, FileCheck2, Hourglass, Printer, Users } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { api } from '@/lib/api'
import { formatDate, formatMoney } from '@/lib/format'
import { Alert, Button, Card, Skeleton } from './ui'

type Measure = { count: number; value: number; withValue: number }
type Overview = {
  today: string
  headline: { effective: Measure; comingUp90: Measure; undecided90: Measure; overdue: Measure; inProgress: number; waitingOver14: number }
  otherCurrencies: { currency: string; count: number; value: number }[]
  renewals: { band: string; count: number; value: number }[]
  howTheyRenew: { kind: string; count: number; value: number }[]
  decisions: { decision: string; count: number }[]
  families: { name: string; count: number; value: number }[]
  suppliers: { top: { id: number; name: string; count: number; value: number }[]; total: number; topShare: number; supplierCount: number }
  pipeline: { stage: string; name: string; count: number; over14: number; oldestDays: number }[]
  months: { month: string; raised: number; effective: number }[]
  owners: { id: number; name: string; active: boolean; effective: number; value: number; comingUp90: number; overdue: number; inProgress: number }[]
  quality: { key: string; label: string; count: number }[]
  control: { unlocks: number; variationsApproved: number; approvalsUndone: number }
}

const money = (v: number) => formatMoney(v, 'AUD', true)
const n = (v: number) => v.toLocaleString('en-AU')
const plural = (v: number, one: string, many = `${one}s`) => `${n(v)} ${v === 1 ? one : many}`
const monthName = (m: string) => new Date(`${m}-01T00:00:00`).toLocaleDateString('en-AU', { month: 'short', year: 'numeric' })

/** A thin bar for magnitude: one hue, rounded at its data end, anchored at the left. Its number is always in words beside it. */
function Bar({ value, max, label }: { value: number; max: number; label: string }) {
  const width = max > 0 ? Math.max((value / max) * 100, value > 0 ? 1.5 : 0) : 0
  return (
    <div className="h-2.5 w-full rounded-sm bg-muted" title={label} aria-hidden>
      <div className="h-full rounded-r-[4px] bg-primary" style={{ width: `${width}%` }} />
    </div>
  )
}

function Tile({ icon, label, value, note, to, tone }: { icon: ReactNode; label: string; value: string; note?: string; to?: string; tone?: 'danger' }) {
  const body = (
    <>
      <span className="flex items-center gap-2 text-sm text-muted-foreground">
        {icon} {label}
      </span>
      <span className={tone === 'danger' ? 'tabular font-display text-3xl font-semibold text-danger' : 'tabular font-display text-3xl font-semibold'}>{value}</span>
      {note && <span className="text-xs text-muted-foreground">{note}</span>}
      {to && (
        <span className="mt-auto flex items-center gap-1 pt-1 text-xs font-medium text-primary">
          See them <ArrowRight aria-hidden className="size-3.5" />
        </span>
      )}
    </>
  )
  return to ? (
    <Link to={to} className="flex flex-col gap-1 rounded-[var(--radius-card)] border border-border bg-card p-4 hover:border-primary">
      {body}
    </Link>
  ) : (
    <Card className="flex flex-col gap-1 p-4">{body}</Card>
  )
}

function Section({ title, note, children }: { title: string; note?: string; children: ReactNode }) {
  return (
    <Card className="flex flex-col gap-3 p-4 break-inside-avoid md:p-5">
      <div>
        <h2 className="font-display text-lg font-semibold">{title}</h2>
        {note && <p className="text-sm text-muted-foreground">{note}</p>}
      </div>
      {children}
    </Card>
  )
}

/** Rows of label, bar and the numbers in words. */
function Bars({ rows, measure }: { rows: { label: ReactNode; key: string; count: number; value?: number; to?: string }[]; measure: 'count' | 'value' }) {
  const max = Math.max(0, ...rows.map((r) => (measure === 'value' ? (r.value ?? 0) : r.count)))
  return (
    <ul className="flex flex-col gap-3">
      {rows.map((r) => {
        const v = measure === 'value' ? (r.value ?? 0) : r.count
        const words = `${plural(r.count, 'contract')}${r.value !== undefined ? `, ${money(r.value)}` : ''}`
        return (
          <li key={r.key} className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-1">
            <span className="min-w-0 truncate text-sm">{r.to ? <Link to={r.to} className="font-medium text-primary hover:underline">{r.label}</Link> : r.label}</span>
            <span className="tabular text-sm text-muted-foreground">{words}</span>
            <div className="col-span-2">
              <Bar value={v} max={max} label={words} />
            </div>
          </li>
        )
      })}
    </ul>
  )
}

export function OverviewReport() {
  const data = useQuery({ queryKey: ['report', 'overview'], queryFn: () => api.get<Overview>('/api/reports/overview') })
  if (data.isPending) return <Skeleton className="h-96 w-full" />
  if (data.isError)
    return (
      <Alert tone="danger" title="We couldn't load the Overview.">
        {(data.error as Error).message} Refresh the page to try again.
      </Alert>
    )
  const o = data.data
  const h = o.headline
  const noValue = h.effective.count - h.effective.withValue
  const renewalLinks: Record<string, string> = {
    Overdue: '/renewals?whose=all&days=30',
    'Next 30 days': '/renewals?whose=all&days=30',
    '31 to 90 days': '/renewals?whose=all&days=90',
    '91 to 180 days': '/renewals?whose=all&days=180',
  }
  const stageLinks: Record<string, string> = { Draft: '/contracts?view=drafts', LegalReview: '/contracts?view=legal', Approval: '/contracts?view=approval' }

  return (
    <section aria-label="Overview" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-muted-foreground">
          As at {formatDate(o.today)}. Values are in AUD{noValue > 0 && `; ${plural(noValue, 'Effective contract has', 'Effective contracts have')} no value, so they're counted but not in the totals`}
          {o.otherCurrencies.length > 0 && `; also ${o.otherCurrencies.map((c) => `${plural(c.count, 'contract')} in ${c.currency} (${formatMoney(c.value, c.currency, true)})`).join(', ')}`}.
        </p>
        <Button className="print:hidden" icon={<Printer aria-hidden className="size-4" />} onClick={() => window.print()}>
          Print or save as PDF
        </Button>
      </div>

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-5">
        <Tile icon={<FileCheck2 aria-hidden className="size-4" />} label="Effective contracts" value={n(h.effective.count)} note={`${money(h.effective.value)} in total`} to="/contracts?view=all" />
        <Tile
          icon={<CalendarClock aria-hidden className="size-4" />}
          label="Coming up in 90 days"
          value={n(h.comingUp90.count)}
          note={`${money(h.comingUp90.value)} at stake; ${n(h.undecided90.count)} without a decision`}
          to="/renewals?whose=all&days=90"
        />
        <Tile
          icon={<AlertTriangle aria-hidden className="size-4" />}
          label="Overdue decisions"
          value={n(h.overdue.count)}
          note={`${money(h.overdue.value)}: notice or end date passed with no decision`}
          to="/renewals?whose=all&days=30"
          tone={h.overdue.count > 0 ? 'danger' : undefined}
        />
        <Tile icon={<Hourglass aria-hidden className="size-4" />} label="On the way" value={n(h.inProgress)} note={`${n(h.waitingOver14)} waiting over 14 days in their stage`} to="/reports?tab=pipeline" />
        <Tile
          icon={<Users aria-hidden className="size-4" />}
          label="Top 10 suppliers"
          value={`${o.suppliers.topShare}%`}
          note={`of the value, across ${plural(o.suppliers.supplierCount, 'supplier')}`}
        />
      </div>

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <Section title="Renewals ahead" note="Effective contracts by their next notice deadline or end date, as on Renewals. Contracts that roll on or continue until replaced aren't at risk, so they aren't here.">
          <Bars measure="value" rows={o.renewals.map((r) => ({ key: r.band, label: r.band, count: r.count, value: r.value, to: renewalLinks[r.band] }))} />
        </Section>

        <Section title="How they renew" note="Effective contracts.">
          <Bars measure="count" rows={o.howTheyRenew.map((r) => ({ key: r.kind, label: r.kind, count: r.count, value: r.value }))} />
          {o.decisions.length > 0 && (
            <p className="text-sm text-muted-foreground">
              Decisions recorded: {o.decisions.map((d) => `${d.decision} ${n(d.count)}`).join(', ')}.
            </p>
          )}
        </Section>
      </div>

      <Section title="By owner" note="Each owner's contracts. Click a name to see their contracts; overdue first.">
        <div className="overflow-x-auto">
          <table className="w-full min-w-[40rem] text-left text-sm">
            <thead className="border-b border-border text-xs text-muted-foreground">
              <tr>
                <th scope="col" className="py-2 pr-3 font-medium">Owner</th>
                <th scope="col" className="py-2 pr-3 text-right font-medium">Effective</th>
                <th scope="col" className="py-2 pr-3 text-right font-medium">Value (AUD)</th>
                <th scope="col" className="py-2 pr-3 text-right font-medium">Coming up in 90 days</th>
                <th scope="col" className="py-2 pr-3 text-right font-medium">Overdue decisions</th>
                <th scope="col" className="py-2 text-right font-medium">On the way</th>
              </tr>
            </thead>
            <tbody>
              {o.owners.map((w) => (
                <tr key={w.id} className="border-b border-border last:border-0">
                  <th scope="row" className="py-2 pr-3 font-normal">
                    <Link to={`/contracts?view=all&owner=${w.id}`} className="font-medium text-primary hover:underline">
                      {w.name}
                    </Link>
                    {!w.active && <span className="ml-2 text-xs text-muted-foreground">(no longer active)</span>}
                  </th>
                  <td className="tabular py-2 pr-3 text-right">{n(w.effective)}</td>
                  <td className="tabular py-2 pr-3 text-right">{money(w.value)}</td>
                  <td className="tabular py-2 pr-3 text-right">{n(w.comingUp90)}</td>
                  <td className={w.overdue > 0 ? 'tabular py-2 pr-3 text-right font-semibold text-danger' : 'tabular py-2 pr-3 text-right'}>{n(w.overdue)}</td>
                  <td className="tabular py-2 text-right">{n(w.inProgress)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Section>

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <Section title="By category family" note="Effective contracts by value.">
          <Bars measure="value" rows={o.families.slice(0, 10).map((f) => ({ key: f.name, label: f.name, count: f.count, value: f.value }))} />
          {o.families.length > 10 && <p className="text-xs text-muted-foreground">And {plural(o.families.length - 10, 'more family', 'more families')}.</p>}
        </Section>

        <Section title="Top 10 suppliers" note={`By the value of their Effective contracts: ${o.suppliers.topShare}% of ${money(o.suppliers.total)}.`}>
          <Bars measure="value" rows={o.suppliers.top.map((s) => ({ key: String(s.id), label: s.name, count: s.count, value: s.value, to: `/suppliers/${s.id}` }))} />
        </Section>
      </div>

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <Section title="On the way" note="Contracts in each stage now, and how long they've waited there.">
          <ul className="flex flex-col divide-y divide-border">
            {o.pipeline.map((s) => (
              <li key={s.stage} className="flex flex-wrap items-baseline justify-between gap-2 py-2 text-sm">
                {stageLinks[s.stage] ? (
                  <Link to={stageLinks[s.stage]} className="font-medium text-primary hover:underline">
                    {s.name}
                  </Link>
                ) : (
                  <span className="font-medium">{s.name}</span>
                )}
                <span className="tabular text-muted-foreground">
                  {plural(s.count, 'contract')}
                  {s.count > 0 && `; ${n(s.over14)} over 14 days; longest ${plural(s.oldestDays, 'day')}`}
                </span>
              </li>
            ))}
          </ul>
        </Section>

        <Section title="The last 12 months" note="New contracts raised here, and contracts that became Effective (contracts brought in from Medius aren't counted).">
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead className="border-b border-border text-xs text-muted-foreground">
                <tr>
                  <th scope="col" className="py-1.5 pr-3 font-medium">Month</th>
                  <th scope="col" className="py-1.5 pr-3 text-right font-medium">Raised</th>
                  <th scope="col" className="py-1.5 text-right font-medium">Became Effective</th>
                </tr>
              </thead>
              <tbody>
                {o.months.map((m) => (
                  <tr key={m.month} className="border-b border-border last:border-0">
                    <th scope="row" className="py-1.5 pr-3 font-normal">{monthName(m.month)}</th>
                    <td className="tabular py-1.5 pr-3 text-right">{n(m.raised)}</td>
                    <td className="tabular py-1.5 text-right">{n(m.effective)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Section>
      </div>

      <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
        <Section title="Data quality" note="Gaps worth filling, mostly from the move from Medius.">
          <ul className="flex flex-col divide-y divide-border">
            {o.quality.map((q) => (
              <li key={q.key} className="flex items-baseline justify-between gap-3 py-2 text-sm">
                <span>{q.label}</span>
                <span className="tabular font-medium">{n(q.count)}</span>
              </li>
            ))}
          </ul>
        </Section>

        <Section title="Control" note="The last 30 days.">
          <ul className="flex flex-col divide-y divide-border">
            <li className="flex items-baseline justify-between gap-3 py-2 text-sm">
              <span>Emergency unlocks</span>
              <span className="tabular font-medium">{n(o.control.unlocks)}</span>
            </li>
            <li className="flex items-baseline justify-between gap-3 py-2 text-sm">
              <span>Variations approved</span>
              <span className="tabular font-medium">{n(o.control.variationsApproved)}</span>
            </li>
            <li className="flex items-baseline justify-between gap-3 py-2 text-sm">
              <span>Approvals undone</span>
              <span className="tabular font-medium">{n(o.control.approvalsUndone)}</span>
            </li>
          </ul>
        </Section>
      </div>
    </section>
  )
}
