# PaneBeacon

**在 WSL 按需运行会话，在 Windows 胶囊实时看进度、Token 用量并快捷回复选择。**

[安装工作台](docs/INSTALL.md#wsl)　·　[连接 Windows](docs/INSTALL.md#windows)　·　[运行测试](tests/)　·　[安全与隐私](SECURITY.md)

## 核心能力

- **WSL 按需工作台（`pane-beacon`）**：启动或重连默认只打开 `Code`、`Tokens`、`Processes`、`Home`，**不再强制拉起后台 `AGY` 或 `Codex`**；在 `Home` 中按 `Enter` 或 `n` / `Ctrl+n` 才按需启动。
- **三层返回与预览**：支持 `Ctrl+q` 三层返回（对话 → 会话列表 → 首页 → 暂离）、宽屏分栏防抖实时预览（`↑`/`↓`，`Ctrl+b P` 开关）以及 `Ctrl+n` 统一新建会话。
- **实时 Token 记账（`pane-beacon-tokens`）**：支持 AGY 抗压缩累计统计、Codex 只读 SQLite 历史回填与 MCP 零重复升级、`Tokens` 交互窗格、状态栏实时显示和 `token-daily.tsv` 每日归档。
- **Windows 桌面胶囊（零弹窗）**：内置多尺寸 `.ico` 应用图标与 6 态动态系统托盘徽章、Win11 原生圆角阴影、位置/置顶/页签持久化、休眠唤醒自动重连。
- **明确完成状态**：统一使用 `执行中` / `已完成` / `等待中` / `待选择` / `已中断` / `异常`，不弹通知气泡或对话框。
- **快捷点选与简短回复**：自动识别 `AGY` / `Codex` 终端内的待选菜单，支持在展开面板直接点击（权限/信任/命令确认项需 5 秒内二次点击确认）及内嵌中文输入栏发送简短回复。

## 目录结构

| 目录 | 说明 | 核心入口 |
| --- | --- | --- |
| [`docs/`](docs/) | 安装、配置、回退与测试说明 | [安装指南](docs/INSTALL.md) · [测试指南](docs/TESTING.md) |
| [`wsl/`](wsl/) | tmux 工作台、Token 记账器、状态与桥接脚本 | [pane-beacon](wsl/files/bin/pane-beacon) · [pane-beacon-tokens](wsl/files/bin/pane-beacon-tokens) · [home.py](wsl/files/lib/pane-beacon/home.py) · [status.py](wsl/files/lib/pane-beacon/status.py) · [bridge.py](wsl/files/lib/pane-beacon/bridge.py) |
| [`windows/`](windows/) | Windows 悬浮胶囊源码、图标生成器与构建脚本 | [Source.cs](windows/Source.cs) · [Capsule.cs](windows/Capsule.cs) · [generate_icon.py](windows/generate_icon.py) · [build.ps1](windows/build.ps1) |
| [`tests/`](tests/) | 隔离测试套件（WSL + Windows） | [wsl_test.py](tests/wsl_test.py) · [SourceTests.cs](tests/SourceTests.cs) |

## 安全与隐私

- 仓库**不含**任何个人配置、用户名、发行版名、会话记录、截图或编译产物。
- Windows 端仅通过 EXE 旁的本地 `source.conf` 指定目标 WSL 发行版与非 `root` 用户；未配置或 WSL 离线时绝不冷启动 WSL。
- 详见 [SECURITY.md](SECURITY.md) 与 [MIT 许可证](LICENSE)。
