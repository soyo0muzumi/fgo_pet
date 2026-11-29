import Schema from '@deepseek-ai/schemastery'
import { canonicalizeCronExpression } from '@deepseek-ai/dsh-schedule'

const cron = (fallback: string, label: string) => Schema.transform(Schema.string(), canonicalizeCronExpression, true)
  .default(fallback).description(label).volatile()

export const Config = Schema.object({
  stageEndpointOverride: Schema.string().default('').description('Stage 发现文件的绝对路径，留空使用默认路径').volatile(),
  proactive: Schema.object({
    mode: Schema.union(['off', 'gentle', 'active']).default('gentle').description('主动搭话频率').volatile(),
    minCooldownMinutes: Schema.number().min(5).max(240).default(30).description('最小冷却分钟数').volatile(),
    dailyBudget: Schema.natural().max(24).default(8).description('每日主动搭话上限').volatile(),
  }).default({}),
  patrol: Schema.object({
    enabled: Schema.boolean().default(true).description('启用巡检与日记').volatile(),
    cron: cron('0 9 * * *', '巡检时间，使用本地时区的五段 Cron'),
    catchUpOnStartup: Schema.boolean().default(true).description('启动后补跑当天已错过的巡检').volatile(),
    topics: Schema.array(String).max(20).default([]).description('使用 DSH 搜索服务巡检的主题').volatile(),
    dailyDiaryCron: cron('30 22 * * *', '当日日记的五段 Cron'),
  }).default({}),
  voice: Schema.object({
    ttsMode: Schema.union(['off', 'proactive_only', 'all_replies']).default('off').description('语音播报模式').volatile(),
    preferPluginService: Schema.string().default('').description('实现 Mash WAV 接口的 Cordis 服务名称').volatile(),
    enableSttBridge: Schema.const(false).default(false).description('预留语音输入').volatile(),
    enableRealtimeVoice: Schema.const(false).default(false).description('预留实时语音').volatile(),
  }).default({}),
  storage: Schema.object({
    dataDir: Schema.string().default('').description('存档绝对路径，留空使用 DSH_HOME/mash-data'),
    maxArchivedLettersPerRole: Schema.natural().min(1).max(5000).default(500).description('每个角色保留的封存信笺数').volatile(),
  }).default({}),
})
export type MashPluginConfig = ReturnType<typeof Config>
