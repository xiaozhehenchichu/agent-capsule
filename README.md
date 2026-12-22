# PaneBeacon

**在 WSL 操作会话，在 Windows 一眼看进度。**

[安装工作台](docs/INSTALL.md#wsl)　·　[连接 Windows](docs/INSTALL.md#windows)　·　[运行测试](tests/)　·　[安全与隐私](SECURITY.md)

已下载 Releases 运行包？按包内的 `快速开始.md` 配置即可，Windows 端无需编译。

![本地状态流示意图。WSL 中的 AGY 和 Codex 向 Windows 提供只读快照，示例状态为运行中和已回复。](docs/assets/status-flow.svg)

## 为什么做 PaneBeacon

我平时在 WSL 里跑 Codex 的 Dot 会话。切回 Windows 写代码后，想知道刚才那轮还在跑、在等我输入，还是已经回复了，就得切回终端找原窗口。

现在我看一眼桌面胶囊，**需要介入时才回到原会话**。

*I built PaneBeacon to keep an eye on my Codex Dot sessions while working in Windows. All session controls stay in WSL.*

## 两端怎么用

| [WSL 工作台](wsl/) | [Windows 状态灯](windows/) |
| --- | --- |
| 运行 `pane-beacon`，用方向键选择 AGY 或 Codex，按回车进入。 | 胶囊显示最近一轮的状态。单击查看面板开关和事件时间，拖动可换位置。 |
| 输入、审批、阅读对话和验证结果都在原会话中完成。 | 只读本地状态快照，不显示对话、不发指令、不代批。 |

面板已打开时仍可能显示「无事件」。启用[状态钩子](docs/INSTALL.md#状态钩子)后，「待定」可能表示正在等待输入或处理后台任务。「已回复」只表示本轮回复结束，工程是否成功还要看产物和测试。

## 目录介绍

点击目录名查看该目录的文件说明，或从右侧链接直接打开源码与指南。

| 目录 | 这里有什么 | 从哪里看起 |
| --- | --- | --- |
| [`docs/`](docs/) | 从安装工作台到连接桌面胶囊的分步说明 | [安装与回退](docs/INSTALL.md) · [测试指南](docs/TESTING.md) |
| [`wsl/`](wsl/) | 创建和复用 tmux 会话，接收 AGY、Codex 事件并生成本地快照 | [工作台入口](wsl/files/bin/pane-beacon) · [钩子模板](wsl/templates/) · [状态脚本](wsl/files/lib/pane-beacon/status.py) |
| [`windows/`](windows/) | 读取指定 WSL 用户的快照，在桌面胶囊里显示进度 | [读取与校验](windows/Source.cs) · [界面与交互](windows/Capsule.cs) · [构建脚本](windows/build.ps1) |
| [`tests/`](tests/) | 用模拟事件验证工作台、来源切换和失联恢复 | [WSL 隔离测试](tests/wsl_test.py) · [Windows 来源测试](tests/SourceTests.cs) |

**跟着一次回复读源码**　[status.py](wsl/files/lib/pane-beacon/status.py) 记录回复事件并生成快照 → [Source.cs](windows/Source.cs) 校验和解析快照 → [Capsule.cs](windows/Capsule.cs) 把 `reply` 显示为「已回复」。

[安全与隐私](SECURITY.md) · [来源与依赖](NOTICE.md) · [MIT 许可证](LICENSE)

**源码预览版** · 需要 Windows 11 x64 和 WSL。真实 CLI 钩子、跨发行版切换和多屏缩放尚未完整验证。详见[测试范围](docs/TESTING.md#预览限制)。
