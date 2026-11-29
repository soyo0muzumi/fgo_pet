import { createCronScheduleRecord, resolveCronOccurrence, ScheduleId } from '@deepseek-ai/dsh-schedule'
import type { MashPluginConfig } from './config.js'
import { State } from './state.js'
import { audit } from './wire.js'

const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone
const date = (at: number, zone: string) => {
  const parts = new Intl.DateTimeFormat('en', {timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit'}).formatToParts(at)
  return ['year', 'month', 'day'].map(key => parts.find(part => part.type === key)?.value).join('-')
}
const record = (expression: string, zone: string, after: number) =>
  createCronScheduleRecord(ScheduleId('mash'), 'Mash', {expression, time_zone: zone}, after, 'Mash')

export function occurrenceToday(expression: string, zone: string, now: number) {
  const candidate = record(expression, zone, now - 36 * 60 * 60 * 1000)
  if (Date.parse(candidate.scheduledAt) > now) return null
  const due = resolveCronOccurrence(candidate, now)
  const today = date(now, zone)
  return date(Date.parse(due.occurrenceAt), zone) === today ? today : null
}

type Kind = 'patrol' | 'diary'
export class Schedule {
  private timer?: ReturnType<typeof setTimeout>
  private generation = 0
  private running = new Set<string>()
  constructor(private state: State, private config: MashPluginConfig, private role: () => string | undefined,
    private run: (kind: Kind, role: string, date: string) => Promise<boolean>) {}
  stop() { clearTimeout(this.timer); this.generation++ }
  start(catchUp: boolean) {
    this.stop()
    if (!this.config.patrol.enabled.get()) return
    const generation = this.generation
    const rules = {patrol: this.config.patrol.cron.get(), diary: this.config.patrol.dailyDiaryCron.get()}
    const next = (now: number) => Object.fromEntries(Object.entries(rules)
      .map(([kind, expression]) => [kind, Date.parse(record(expression, timeZone, now).scheduledAt)])) as Record<Kind, number>
    const arm = (targets: Record<Kind, number>) => {
      const delay = Math.min(...Object.values(targets)) - Date.now()
      this.timer = setTimeout(() => {
        if (generation !== this.generation) return
        const now = Date.now()
        const upcoming = next(now)
        for (const kind of ['patrol', 'diary'] as const) {
          if (targets[kind] <= now) {
            const due = occurrenceToday(rules[kind], timeZone, now)
            if (due) this.dispatch(kind, due)
          } else upcoming[kind] = targets[kind]
        }
        arm(upcoming)
      }, Math.max(1, Math.min(delay, 2_147_483_647)))
    }
    if (catchUp && this.config.patrol.catchUpOnStartup.get()) {
      const due = occurrenceToday(rules.patrol, timeZone, Date.now())
      if (due) this.dispatch('patrol', due)
    }
    arm(next(Date.now()))
  }
  private dispatch(kind: Kind, day: string) {
    const role = this.role()
    if (!role) return
    const key = role + '/' + kind
    const admission = this.state.load<Record<string, string>>(role, 'schedule', {})
    if (admission[kind] === day || this.running.has(key)) return
    this.running.add(key)
    audit('schedule.' + kind, 'dispatched')
    void this.run(kind, role, day).then(completed => {
      if (!completed) return
      const latest = this.state.load<Record<string, string>>(role, 'schedule', {})
      this.state.save(role, 'schedule', {...latest, [kind]: day})
      audit('schedule.' + kind, 'completed')
    }).catch(error => audit('schedule.' + kind, 'failed', undefined, error)).finally(() => this.running.delete(key))
  }
}
