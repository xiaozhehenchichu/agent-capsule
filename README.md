# AgentCapsule

**WSL AI Agent 按需工作台 + Windows 零打扰桌面胶囊**  
*On-demand WSL tmux workbench & zero-popup Windows desktop capsule for CLI AI agents — live status, real-time token ledger, and safe quick-choice replies.*

![AgentCapsule 本地状态流](docs/assets/status-flow.svg)

[安装工作台](docs/INSTALL.md#wsl)　·　[连接 Windows](docs/INSTALL.md#windows)　·　[运行测试](tests/)　·　[安全与隐私](SECURITY.md)

## 为什么是 AgentCapsule

在 WSL 里同时跑多个 CLI AI Agent（如 `AGY` / `Codex`），切窗口看进度、算 Token 消耗、处理确认菜单往往打断心流。**AgentCapsule** 把 WSL 终端工作台与 Windows 桌面悬浮胶囊拧成一个轻量、安全、零打扰的本地闭环：

1. **按需工作台（`agent-capsule`）**  
   启动或重连默认只打开 `Code`、`Tokens`、`Processes`、`Home`，**绝不后台强拉 `AGY` 或 `Codex`**；在 `Home` 中按 `Enter` 或 `n` / `Ctrl+n` 才按需启动。内置 `Ctrl+q` 三层返回（对话 → 会话列表 → 首页 → 暂离）与宽屏防抖实时预览（`↑`/`↓`，`Ctrl+b P` 开关）。
2. **零打扰 Windows 胶囊（`AgentCapsule.exe`）**  
   单文件 WinForms 悬浮胶囊，内置多尺寸 `.ico` 图标与 6 态动态系统托盘徽章、Win11 原生圆角阴影、边缘吸附、偏好持久化与休眠唤醒自动重连。**零弹窗、零气泡**，统一展示 `执行中` / `已完成` / `等待中` / `待选择` / `已中断` / `异常`。
3. **实时 Token 记账（`agent-capsule-tokens`）**  
   AGY 抗压缩累计统计、Codex 只读 SQLite 历史回填与 MCP 零重复升级、`Tokens` 交互窗格、tmux 状态栏实时更新、`token-daily.tsv` 每日归档，并通过 `same:<tag>` 缓存低开销同步至 Windows 胶囊。
4. **安全快捷点选与简短回复**  
   仅在内存中识别终端底部交互菜单（严格过滤普通正文与会话目录列表），支持展开面板直接点选（涉及权限 / 信任 / 删除 / 命令执行项需 **5 秒内二次点击确认**）及内嵌中文输入栏发送简短回复。

## 快速开始

### 1. WSL 端

```bash
/usr/bin/python3 -I -B wsl/install.py check     # 仅检查冲突，不写入
/usr/bin/python3 -I -B wsl/install.py install   # 安装 5 个脚本并记录 SHA-256
```

完成后运行 `agent-capsule` 进入按需工作台，或 `agent-capsule --tokens` 查看实时 Token 统计。环境变量（如 `AGENT_CAPSULE_EAGER_AGENTS=0`、`AGENT_CAPSULE_AUTO_PREVIEW=1`）详见 [安装指南](docs/INSTALL.md)。

### 2. Windows 端

```powershell
.\windows\build.ps1 -Test
```

将 `windows\source.conf.example` 复制为 `windows\bin\source.conf`，填入目标 WSL 发行版与非 `root` Linux 用户名，双击运行 `windows\bin\AgentCapsule.exe` 即可。

## 目录结构

| 目录 | 说明 | 核心入口 |
| --- | --- | --- |
| [`docs/`](docs/) | 安装、配置、回退与测试说明 | [安装指南](docs/INSTALL.md) · [测试指南](docs/TESTING.md) |
| [`wsl/`](wsl/) | tmux 工作台、Token 记账器、状态与桥接脚本 | [agent-capsule](wsl/files/bin/agent-capsule) · [agent-capsule-tokens](wsl/files/bin/agent-capsule-tokens) · [home.py](wsl/files/lib/agent-capsule/home.py) · [status.py](wsl/files/lib/agent-capsule/status.py) · [bridge.py](wsl/files/lib/agent-capsule/bridge.py) |
| [`windows/`](windows/) | Windows 悬浮胶囊源码、图标生成器与构建脚本 | [Source.cs](windows/Source.cs) · [Capsule.cs](windows/Capsule.cs) · [generate_icon.py](windows/generate_icon.py) · [build.ps1](windows/build.ps1) |
| [`tests/`](tests/) | 隔离测试套件（WSL + Windows） | [wsl_test.py](tests/wsl_test.py) · [SourceTests.cs](tests/SourceTests.cs) |

## 安全与隐私

- 仓库**不含**任何个人配置、用户名、发行版名、会话记录、截图或编译产物。
- Windows 端仅通过 EXE 旁本地 `source.conf` 指定目标 WSL 发行版与非 `root` 用户；未配置或目标发行版离线时**绝不冷启动 WSL**。
- 状态文件仅保存 `{boot, state, ts}`，Token 账本仅记录数值计数；终端待选菜单仅在内存中解析，不落盘对话正文。
- 详见 [SECURITY.md](SECURITY.md) 与 [MIT 许可证](LICENSE)。
