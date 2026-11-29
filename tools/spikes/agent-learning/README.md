# Agent 运行机制学习实验（非生产）

这是一个仅用 Python 标准库的教学探针。使用合成任务和脚本化模型，
不调用真实模型、不访问 FGO Pet 数据，也不依赖 Pi、Hermes 或 LangGraph。
它展示三种可以组合的机制，不是三种框架的完整实现或性能比较。

在此目录运行：

```powershell
python demo.py loop
python demo.py memory
python demo.py workflow
python demo.py workflow --decision approve
python demo.py workflow --decision approve
```

## 观察什么

- `loop`：模型请求查询任务，收到工具结果后查询可用时间，然后给提案。
  每个 assistant 工具调用都有对应的 `tool_call_id` 结果消息。
- `memory`：加入合成偏好和技能文本。只有 60 分钟可用，默认先安排 60 分钟的
  演示准备；偏好先整理会议记录时，先安排 30 分钟的会议记录。
  注意：偏好如何影响选择由 mock 明确写死，技能文本也不会被 mock 真正理解。
  此实验不能证明模型会遵守技能或正确使用记忆。
- `workflow`：运行循环产生提案，保存检查点后退出；另一个进程收到 approve
  才将任务 ID 写入模拟业务状态；再次 approve 不重复执行。reject 会结束流程而不写入任务。
  恢复不重跑模型循环。

默认检查点位于系统临时目录 `fgo-agent-learning/checkpoint.json`。
一个状态文件代表一个实验任务；要做新实验，用 `--state` 指定新的临时文件。
这是单进程、串行恢复探针，不支持多个进程同时提交。

失败和预算实验：

```powershell
python demo.py loop --fail-tool
python demo.py loop --max-steps 1
```

应分别看到 `SIMULATED_TOOL_UNAVAILABLE` 和 `STEP_LIMIT`，没有最终提案。

## 阅读顺序

先读 `run_loop`（运行内核），再读 `mock_model`（模型边界），最后读 `workflow`
（外层业务流程）。关注消息与状态如何变化，不必先研究项目所有源码。

Pi 提供可嵌入的工具循环、事件和运行控制；Hermes 在持续助手中结合记忆、技能和会话；
LangGraph 提供图状态、持久执行与暂停恢复。这个探针分别提取它们涉及的部分机制。

下一步可以替换 `mock_model` 为真实模型适配器，保留工具和流程，观察模型实际选择。
当前检查点与模拟业务写入在同一文件中原子保存；真实数据库或外部 API 的副作用
仍需事务、幂等键或结果核对，不能依靠检查点自动获得“恰好执行一次”的保证。
