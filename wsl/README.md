# WSL 工作台

在 WSL 中进入 AGY 或 Codex，继续输入、审批和查看结果。用 F6 返回首页，或在首页按 Ctrl+Q 暂离，后台会话继续运行。

| 文件 | 用途 |
| --- | --- |
| [install.py](install.py) | 检查冲突，安装到当前用户目录，按安装记录回退 |
| [pane-beacon](files/bin/pane-beacon) | 按项目创建或复用 tmux 会话 |
| [home.py](files/lib/pane-beacon/home.py) | 显示窗口列表，处理方向键、回车和暂离操作 |
| [status.py](files/lib/pane-beacon/status.py) | 将轮次事件保存为本地状态，供 Windows 查询快照 |
| [AGY 模板](templates/AGY.hooks.json.example) · [Codex 模板](templates/Codex.hooks.json.example) | 人工审核后按需合并的事件条目 |

只打开面板不会产生轮次事件。若桌面一直显示「无事件」，请先确认对应工具的钩子已启用。

[安装与回退](../docs/INSTALL.md) · [配置状态钩子](../docs/INSTALL.md#状态钩子) · [项目首页](../README.md)
