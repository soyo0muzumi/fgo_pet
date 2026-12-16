# Chibi 交互部位与分片规范（`chibi-interaction/1`）

本文档说明 Stage R4 Chibi 角色包中通用身体部位命中规范（`chibi-interaction/1`）、角色包动作分片存储（`clipFiles`）以及无新资产时的自动降级规则。

## 1. 标准部位与交互映射

`stage/chibi.json` 可选包含顶层 `"interaction"` 对象（`schema: "chibi-interaction/1"`）。运行时据此统一驱动**拖拽（Hold & Drag）**、**点击/轻抚（Tap / Rub）** 与 **待机微动作（Idle Fidgets）**：

| 标准 Zone ID | 默认优先级 | 拖拽动作 (`drag.clip`) | 点击/轻抚 (`tap.clip`) | 无专属 clip 时的自动降级 |
| --- | --- | --- | --- | --- |
| `cheek` *(点击子区)* | 30 | `drag_alias: "head"` | `poke_cheek` | 拖拽走 `head`，点击降级 `react_touch` + `shy` |
| `hand` *(区分左右)* | 25 | `drag_hand` *(可只做右侧，左侧水平镜像)* | `react_hand` | 拖拽降级 `drag-land`，点击降级 `react_touch` |
| `head` | 20 | `drag_head` | `head_pat` | 拖拽降级 `drag-land`，点击降级 `react_touch` + `happy` |
| `collar` *(默认兜底)* | 15 | `drag_collar` | `react_touch` | 拖拽降级 `drag-land` |
| `leg` | 15 | `drag_leg` | `react_leg` | 拖拽降级 `drag-land`，点击降级 `react_touch` |
| `torso` | 10 | `drag_torso` | `react_touch` / `react_touch_alt` | 拖拽降级 `drag-land`，点击降级 `react_touch` |

### 命中几何 (`hit`)

每个部位按 `priority` 从高到低匹配，支持三类模型无关几何声明（均在 512×512 右向模型坐标系下）：

- `anchor`：绑定 `head_anchor.center_px`，配合 `offset_px` 与 `radius_px` 或 `size_px`；
- `socket`：绑定 `prop_sockets`（如 `hand_socket_l` / `hand_socket_r`），可配合 `sided: true` 与 `left` / `right` 分别定义；
- `bbox_norm`：以当前帧可见 Alpha 包围盒归一化为 `[x0, y0, x1, y1]`（`0 <= x0 < x1 <= 1`、`0 <= y0 < y1 <= 1`），无需额外骨骼即可生效。

### 拖拽段落与弹簧物理

- `drag_*` clip 的标准段落：`lift`（once）→ `hold`（loop）→ 可选 `hold_long`（loop，悬空超时切换）→ 可选 `drag_left` / `drag_right` / `drag_up` / `drag_down` → `land`（once）；另有可选 `land_dizzy`（连续拎起或剧烈摇晃后落地触发）。
- `drag.physics`（`max_tilt_deg`、`stiffness`、`damping`）与 `anchor_lock_ms`（0–400 ms）用于驱动绕部位支点 `pivot_px` / `pivot_socket` 的光标吸附与弹簧阻尼摆动。`ReduceMotion` 开启时自动跳过动态位移与弹簧倾斜。

## 2. 角色包分片与容量限制（`clipFiles`）

为避免新增动作导致单个 `stage/chibi.json` 超过 `PackArchivePolicy.Production` 的单文件 **64 MB** 上限（总解压上限为 512 MB / 1024 文件），`stage/chibi.json` 支持与 `clipPngUris` 并列的可选 `"clipFiles"` 映射：

```json
{
  "clips": { "...": "..." },
  "clipPngUris": { "sit": { "1": "data:image/webp;base64,..." } },
  "clipFiles": {
    "drag_head": { "path": "stage/clips/drag_head.json", "sha256": "<64-hex>" }
  },
  "interaction": { "schema": "chibi-interaction/1", "zones": [ "..." ] }
}
```

- 每个分片文件必须是 `package.json` 的 `files[]` 中声明的 `.json` 文件（单分片上限 **16 MB**），内容为 `{ "<frameIndex>": "data:image/webp;base64,..." }`，安装与按需读取（`character.bundle?clip=<id>`）均执行路径安全校验与定长 SHA-256 校验。
- 同一 `clip` ID 不得同时出现在 `clipPngUris` 与 `clipFiles` 中。未提供 `interaction` 或 `clipFiles` 的旧角色包完全保持兼容。
