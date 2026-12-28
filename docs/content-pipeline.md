# FGO Pet 内容管线使用说明

## 角色包的显示能力

三档角色包使用相同的 `.fgopetpack` 数据格式。每档均提供静态预览，应用按包清单校验路径、类型和已声明的哈希。

| 档位 | 作者提供 | 运行时显示与降级 |
| --- | --- | --- |
| 静态立绘 | 身体、表情差分、默认外观和预览 | 静态角色。外观暂不可用时显示包内预览。 |
| Live2D | 静态资源、Cubism 模型和可用动作声明 | Live2D 视图在运行时可用时播放模型。Stage R4 的精灵视图使用静态预览保底。 |
| 3D Chibi | 静态资源、动作段、渲染帧、表情贴片与遮挡蒙版 | Stage R4 保留旧片段的 12 fps 节奏。支持动态五官的站姿与专注片段使用 24 fps，触摸片段使用 12 fps。Chibi 资源不可用时显示包内静态预览。 |

准备创作素材时，建议用同一骨架和相机制作基础素体，先验证静态预览和一个坐姿，再替换贴图或发型。身体帧、五官贴片和刘海蒙版应沿用相同相机与锚点。导出可使用 PNG 或无损 WebP 帧，包内只放数据和授权素材。

## 环境

本项目使用 Conda `base` 环境。Windows 命令直接调用以下解释器，避免 `conda run` 转发 Unicode CLI 输出时发生 GBK 编码错误：

```powershell
$FgoPython = 'D:\environments\anaconda\python.exe'
& $FgoPython -m pip install -e . --no-deps
& $FgoPython -m pytest -q
```

`pyproject.toml` 声明运行依赖和开发依赖。当前 base 环境需包含 Pydantic、HTTPX、Typer、pytest 和 respx。

## 数据边界

`--data-root` 必须位于 Git 仓库外。例如：

```text
D:\fgo_unpack\fgo_assets
```

管线在其中创建：

```text
story_cache/
├─ raw/       # 原始 CN/JP 剧情
├─ parsed/    # 无损结构化剧情
├─ catalog/   # 候选目录
└─ reports/   # 不含连续原文的审核报告
```

工具会拒绝把数据根目录设在仓库内部。不要将 `story_cache`、原始图片或发布受限资源复制进 Git。

## 剧情发现与抓取

搜索玛修候选剧情：

```powershell
& $FgoPython -m fgo_pet_content.cli story discover `
  --servant 800100 `
  --data-root D:\fgo_unpack\fgo_assets
```

抓取单个已审核脚本并生成脱敏报告：

```powershell
& $FgoPython -m fgo_pet_content.cli story fetch-script `
  --region CN `
  --script-id 0200040010 `
  --master-root D:\fgo_unpack\out\gamedata\unpack_master `
  --data-root D:\fgo_unpack\fgo_assets
```

默认策略是 CN 优先，CN 返回 404 时回退 JP。原始正文按 SHA-256 内容寻址保存；相同内容不会覆盖既有文件。

## 结构化剧情

解析器维护场景、角色槽位、当前发言槽位、形象 ID、表情 ID 和分支路径。未知演出命令保留名称、参数、原文和行号，但不会中断后续台词解析。

结构化文档仍含完整台词，因此继续保存在仓库外。`reports` 中只保存脚本 ID、来源、数量、未知命令统计和其他脱敏诊断。

## 证据提取

从一个结构化剧情文档提取候选证据：

```powershell
$env:FGO_LLM_API_KEY = '<用户自己的 API Key>'
& $FgoPython -m fgo_pet_content.cli evidence extract `
  --parsed-document D:\fgo_unpack\fgo_assets\story_cache\parsed\CN\0200040010\<hash>.json `
  --output D:\fgo_unpack\fgo_assets\story_cache\catalog\mash-evidence.jsonl `
  --base-url https://api.example.com/v1 `
  --model model-name
```

API 必须兼容 `/chat/completions` 和 JSON Schema structured output。每张候选卡必须引用当前窗口内的脚本、场景和台词序号；越界引用和直接复制台词的 claim 会被拒绝。

API Key 只从命令参数或 `FGO_LLM_API_KEY` 环境变量读取，不写入缓存、报告或 Git。

## 人工审核与人格编译

候选证据默认是 `pending`。批准一张证据：

```powershell
& $FgoPython -m fgo_pet_content.cli evidence review `
  --evidence-file D:\fgo_unpack\fgo_assets\story_cache\catalog\mash-evidence.jsonl `
  --evidence-id ev-example `
  --decision approved `
  --notes '已核对场景与上下文'
```

编译已审核证据：

```powershell
& $FgoPython -m fgo_pet_content.cli persona compile `
  --evidence-file D:\fgo_unpack\fgo_assets\story_cache\catalog\mash-evidence.jsonl `
  --output-dir D:\fgo_unpack\fgo_assets\packages\mash
```

只有 `approved` 状态会进入输出。Core、Style、Context/Flavor 分别写入常驻人格、语言风格和按需知识层；同一脚本的重复证据只计为一个独立来源。

## 清理与重建

- 删除单个哈希目录只会使该版本在下次执行时重新下载或解析。
- 删除 `parsed` 不会删除 `raw`，可以离线重新解析。
- 删除 LLM 候选卡不会影响原始正文和结构化剧情。
- 上游正文哈希变化时，新旧版本并存；审核人员根据差异报告决定是否重新生成证据。
- 不要直接修改 `raw` 文件；需要修正映射时修改配置或解析器并重建派生数据。

## 外观审核与角色包构建

Phase 5.4A 的角色包工具只处理声明式数据和已审核素材，不执行包内脚本，
也不把原始图片路径写入发布物。外观流程固定为：

```text
propose-layout -> inspect preview -> confirm-layout -> export-appearance
-> fill expression-semantics -> pack validate -> pack build
```

对布局不明确的素材，`propose-layout` 会以退出码 2 返回建议文件和确认文件
位置；必须填写人工确认后才能导出。示例：

```powershell
& $FgoPython -m fgo_pet_content.cli art propose-layout `
  --source D:\fgo_unpack\fgo_assets\mash-sheet.png `
  --output D:\fgo_unpack\fgo_assets\mash-layout.json

& $FgoPython -m fgo_pet_content.cli art confirm-layout `
  --proposal D:\fgo_unpack\fgo_assets\mash-layout.json `
  --confirmation D:\fgo_unpack\fgo_assets\mash-layout.confirmation.json `
  --output D:\fgo_unpack\fgo_assets\mash-layout.confirmed.json
```

确认后的布局和显式语义映射传给 `art export-appearance`。导出结果必须通过
哈希、Alpha、尺寸、合成边界和八类核心语义校验；边缘前景、越界和缺失映射
会阻止通过。

角色包项目以 `package.json` 声明身份、版本、能力、外观引用和所有待归档文件：

```powershell
& $FgoPython -m fgo_pet_content.cli pack validate content/packs/official.mash
& $FgoPython -m fgo_pet_content.cli pack build content/packs/official.mash `
  --output D:\fgo_unpack\fgo_assets\releases
```

`pack build` 产生 `.fgopetpack`、外部 `.sha256`、脱敏 QA 报告和变更说明。
`--dry-run` 只验证项目并列出尚未生成的素材，不写入归档。`official.mash` 在
Git 中只保留元数据和配置；PNG 等生成素材需在仓库外生成并单独审核。


## Stage 文件接取动作资源契约

`stage.handoff` 是可选角色包声明，当前版本为 `stage-handoff/1`，通过 `appearance_id` 绑定指定外观。其 `assets` 只允许五项：`timeline.json`、`textures.json`、`textures.bin`、`flows.json`、`flows.gz`，固定存放于 `stage/handoff/`。每项均须列入包清单并提供 SHA-256。角色包不携带 JavaScript；可信渲染器属于 App。二进制路径采用精确白名单，不放开其他二进制文件类型。

安装时核验哈希、数据大小、可达姿势与贴图引用、流场解压上限。运行时按当前角色包版本和外观身份重新核验读取，预热可达动作图后才启用接取命中；贴图解码预算 72 MiB，原始预计算流场预算 32 MiB，浮点流场最多缓存三对。角色切换、不可见或渲染失效时退出交互；旧包或不支持该能力的外观沿用既有附件接收流程。

构建需使用已验收的动作数据和原有 Stage 角色包：

```powershell
python tools/scripts/mash-hermes/build-handoff-pack.py BASE.fgopetpack HANDOFF_ASSET_DIR OUT.fgopetpack --version NEW_VERSION --appearance APPEARANCE_ID
```

命令剔除当前状态机不可达的制作姿势，保留索引及实际使用的原始 512 纹理字节，不会重新压缩贴图或覆盖旧包。正式安装前须使用支持此契约的 App 验证，并检查外观、既有动作与接取动作的视觉衔接。


### P5A: V5 authored gesture migration

The new presentation uses the same 512px logical canvas as the handoff renderer. Frames may use lossless WebP alpha crops and body_origin_px; the renderer must restore that origin (legacy cropped frames are also corrected). authored_facing: "front" preserves asymmetric hairstyle without mirror swapping, runtime_timing: true allows local one-shot timing to derive from the validated 12 fps segment. head_pat.once has the full authored happy tail; poke_cheek.left/right select separate takes with matching expression; greeting keeps reply and timeout branches.

P5A source inventory: assets/workspace/mash-v5-motion/Runtime-P5A/README.md. The dedicated tools/scripts/mash-hermes/build-v5-motion-pack.py constructs a versioned role pack from the P4 pack and selected V5 frames; use --help for paths. It uses the existing clipFiles shard contract, not new executable role code. Other grab / landing and activity assets still need P5B calibration; P5A is not a release replacement.


### P5B: authored personal grab and release

The optional stage-grab/1 metadata is validated before role installation: bounded tracks, ordered frame ranges, full per-frame projected anchors and match indices, alpha bounds, and an optional alternate ankle point. The UI maps pointer travel to initial lift, loops authored hold frames at 12 fps, changes collar direction by nearest registered pose, and releases via a matching source-frame tail. A short/partial lift reverses the reached frames. Native movement follows the calibrated grip as a fraction of the actual WebView viewport (including role scale and monitor DPI); the initial native click offset remains until the authored frame is ready. On release, the matching initial grip is aligned and the window is not clamped or persisted until landing completes. Completion has a bounded timeout; cancelled or changed roles release the native grab.

The optional approved_fx marker restores only the whitelisted original ankle anger image at a validated canvas location. Continuous high-speed reversals can append the existing dizziness recovery after the normal landing. P4 file handoff is not modified. P5A front gesture clips retain their original data. Sources and regeneration instructions: assets/workspace/mash-v5-motion/Runtime-P5B/README.md. Production candidate remains isolated until overall integration and performance acceptance.


### P5C: standing thinking and activity compatibility

The 1.0.16 candidate replaces the older seated thinking render with 44 original lossless V5 frontal frames (12 fps), with authored entry, continuous hold and exit. Normal return to standby plays the exit; returning before reaching the hold reverses only the visible entry frames. Physical head/cheek touches preempt a semantic thinking intent using the existing physical arbitration rather than waiting for the intent timeout. User-facing standby remains standing during the previously disabled seated activities. The required write and sleep clip IDs explicitly share the accepted standing shard through standby_alias; other role packages with their own real clips retain their existing behavior.

Validated source project, expression inputs, raw renders and actual projected head/hand/ankle hit sockets are in assets/workspace/mash-v5-motion/Runtime-P5C. Builder: tools/scripts/mash-hermes/build-v5-activity-pack.py. P5B grab clips, P5A gesture clips and P4 handoff shards are byte-identical. The isolated WPF/WebView2 targeted P5C/P5B/P5A/P4 regressions pass; verify candidate acceptance before replacing installed production packages.

### Accepted V5 local baseline (1.0.26)

The V5 final acceptance covers 37 actions, 92 animation segments, interaction and dialogue voice (23 + 20 local clips), and 15 application foley sounds. The Windows host preloads the foley bank with bounded retries for transient decoder failures; the existing rate limit, mute and voice-duck rules continue to apply. The 43 source clips are local-only and are not embedded in the repository or redistributable host.

Keep the accepted personal role pack and the two voice catalogs together with their SHA-256 manifest in a local authoring archive (`assets/workspace/mash-v5-motion/Production-1.0.26/`). The archive also contains the concise acceptance report. It is intentionally ignored by Git. Keep the hair, motion, handoff authoring inputs and their versioned source inventories separately from build output; do not replace them with the installed executable. The earlier pilot scripts are phase-specific, and should not be treated as an exact rebuild of the later dialogue-voice installation without revalidating their input hashes and voice catalogs.

The wardrobe work should branch from this baseline, preserve character identity and the action/audio contracts, and render only appearance-dependent visuals anew. Treat independent visual packs and personal data as separate inputs; the remote repository contains the application and reproducible tooling, not the user's personal installation.