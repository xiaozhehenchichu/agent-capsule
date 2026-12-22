# PaneBeacon

**在 WSL 操作会话，在 Windows 一眼看进度。**

[安装工作台](docs/INSTALL.md)　·　[连接 Windows](docs/INSTALL.md#windows)　·　[运行测试](docs/TESTING.md)　·　[安全与隐私](SECURITY.md)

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

## 仓库导航

[文档](docs/) · [WSL 入口](wsl/files/bin/pane-beacon) · [Windows 源码](windows/Capsule.cs) · [测试用例](tests/) · [来源与依赖](NOTICE.md) · [MIT 许可证](LICENSE)

**源码预览版** · 需要 Windows 11 x64 和 WSL。真实 CLI 钩子、跨发行版切换和多屏缩放尚未完整验证。详见[测试范围](docs/TESTING.md#预览限制)。
