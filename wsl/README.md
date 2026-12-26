# WSL 工作台

| 文件 | 用途 |
| --- | --- |
| [install.py](install.py) | 检查冲突、安装到 `~/.local/`（含 SHA-256 校验）与按记录回退 |
| [agent-capsule](files/bin/agent-capsule) | 按需工作台入口（`Home`、`Code`、`Tokens`、`Processes` + 按需 `AGY`/`Codex`、三层 `Ctrl+Q`、`Ctrl+N`、预览） |
| [agent-capsule-tokens](files/bin/agent-capsule-tokens) | 实时 Token 记账、Codex 只读 SQLite 回填、交互式 TUI 与状态栏输出 |
| [home.py](files/lib/agent-capsule/home.py) | 单列首页菜单（含实时 Token 条、`[运行中]`/`[按需启动]` 与按需拉起） |
| [status.py](files/lib/agent-capsule/status.py) | 状态钩子记录、重启终态保留、防误触待选项解析与安全 `send` |
| [bridge.py](files/lib/agent-capsule/bridge.py) | 汇总状态、只读 Codex SQLite 计数器与账本增量缓存（`same:<tag>`） |
| [AGY 模板](templates/AGY.hooks.json.example) · [Codex 模板](templates/Codex.hooks.json.example) | 按需手动合并的钩子模板 |

[安装与回退](../docs/INSTALL.md) · [安全与隐私](../SECURITY.md) · [返回首页](../README.md)
